require_relative 'base'

module SketchupLink
  module Commands
    class GetObject < Base
      def execute(request)
        require_keys(request, %w[command id session_token])
        authenticate(request)
        response('get_object', object: SketchupLink.object_registry.get(request['id']).to_h)
      end
    end
  end
end
